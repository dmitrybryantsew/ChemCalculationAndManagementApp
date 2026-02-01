namespace ChemCalculationAndManagementApp.Models
{
    public class PhotoItem
    {
        public ImageSource ImageSource { get; set; }
        public string FilePath { get; set; }

        public PhotoItem(string filePath)
        {
            FilePath = filePath;
            ImageSource = ImageSource.FromFile(filePath);
        }
    }
}